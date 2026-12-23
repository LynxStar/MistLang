properties([
    disableConcurrentBuilds(),
    buildDiscarder(logRotator(numToKeepStr: '30', artifactNumToKeepStr: '10')),
    pipelineTriggers([pollSCM('H/5 * * * *')])
])

timestamps {
    timeout(time: 15, unit: 'MINUTES') {
        node('portable && linux') {
            def revision
            stage('Checkout main') {
                deleteDir()
                revision = checkout([
                    $class: 'GitSCM',
                    branches: [[name: '*/main']],
                    userRemoteConfigs: [[url: 'https://github.com/LynxStar/MistLang.git']]
                ]).GIT_COMMIT
                currentBuild.description = "${revision.take(12)} → mistlang.com"
            }
            stage('Build book') {
                sh 'bash book/publish.sh'
                withEnv(["BOOK_REVISION=${revision}"]) {
                    sh 'printf "%s\n" "$BOOK_REVISION" > book/output/revision.txt'
                }
                sh 'tar -czf book/site.tar.gz -C book/output .'
                archiveArtifacts artifacts: 'book/site.tar.gz', fingerprint: true
            }
            stage('Publish book') {
                withCredentials([
                    sshUserPrivateKey(credentialsId: 'mist-book-deploy-key', keyFileVariable: 'BOOK_SSH_KEY', usernameVariable: 'BOOK_SSH_USER'),
                    file(credentialsId: 'mist-book-known-hosts', variable: 'BOOK_KNOWN_HOSTS'),
                    string(credentialsId: 'mist-book-deploy-host', variable: 'BOOK_SSH_HOST'),
                    string(credentialsId: 'mist-book-revision-url', variable: 'BOOK_REVISION_URL')
                ]) {
                    withEnv(["BOOK_REVISION=${revision}"]) {
                        sh 'bash book/ci/deploy.sh'
                    }
                }
            }
        }
    }
}
